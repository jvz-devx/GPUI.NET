#!/usr/bin/env python3
"""GPUI.NET parity inventory (lane P).

Extracts the public API surface of the pinned upstream GPUI crates (zed-industries/zed @ PIN) and maps every
item to Gpx by name (tools/parity/name-map.tsv + a scan of src/**/*.cs). Output is deterministic: running it
twice on the same inputs produces byte-identical files.

Usage: python3 -I tools/parity/inventory.py [--ref DIR] [--repo DIR] [--out DIR] [--no-verify-pin]
  --ref   pinned upstream checkout (default: <repo>/../.reference/zed-7c643f45, or $GPX_PARITY_REF)
  --repo  GPUI.NET checkout (default: two levels above this script)
  --out   output dir (default: <repo>/docs/parity)
Outputs: upstream-inventory.tsv, coverage.tsv, coverage-summary.tsv.

Clean-room note: this tool reads upstream sources only to list names and locations (API shape). It never copies
code into the product; the TSVs hold identifiers, kinds and file:line references only.
"""
import hashlib
import os
import re
import sys

PIN = "7c643f4538453dab53a963456a0eed06f12fc8c2"

# crate -> tier
TIERS = {
    "gpui": "core",
    "gpui_macros": "macros",
    "gpui_platform": "platform-glue",
    "gpui_shared_string": "support",
    "gpui_util": "support",
    "gpui_tokio": "support",
    "gpui_macos": "backend-mac",
    "gpui_apple": "backend-mac",
    "gpui_windows": "backend-windows",
    "gpui_d3d11": "backend-windows",
    "gpui_linux": "backend-linux",
    "gpui_wgpu": "renderer-wgpu",
    "gpui_web": "out-of-scope",
    "gpui_ios": "out-of-scope",
}

# ----------------------------------------------------------------------------------------------- utilities

def die(msg):
    sys.stderr.write("inventory: " + msg + "\n")
    sys.exit(2)


def read(path):
    with open(path, "r", encoding="utf-8") as f:
        return f.read()


def tsv_escape(s):
    return s.replace("\t", " ").replace("\n", " ")


def write_tsv(path, header, rows):
    data = "\t".join(header) + "\n" + "".join("\t".join(tsv_escape(str(c)) for c in r) + "\n" for r in rows)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(data)


def load_tsv(path):
    rows = []
    if not os.path.exists(path):
        return rows
    for line in read(path).split("\n"):
        if not line.strip() or line.startswith("#"):
            continue
        rows.append(line.split("\t"))
    return rows


def norm(name):
    """Case/underscore-insensitive key. Underscores between two digits survive (w_1_2 != w_12)."""
    s = name.lower()
    out = []
    for i, ch in enumerate(s):
        if ch == "_":
            if 0 < i < len(s) - 1 and s[i - 1].isdigit() and s[i + 1].isdigit():
                out.append("_")
            continue
        out.append(ch)
    return "".join(out)


def match_brace(s, i, open_ch="{", close_ch="}"):
    """s[i] == open_ch; return index of the matching close (s must be comment/string stripped)."""
    depth = 0
    n = len(s)
    while i < n:
        c = s[i]
        if c == open_ch:
            depth += 1
        elif c == close_ch:
            depth -= 1
            if depth == 0:
                return i
        i += 1
    return n - 1

# ----------------------------------------------------------------------------------------------- Rust lexing

def strip_rust(t):
    """Blank comments and the contents of string/char literals (same length, newlines kept)."""
    out = list(t)
    n = len(t)
    i = 0

    def blank(a, b):
        for k in range(a, b):
            if out[k] != "\n":
                out[k] = " "

    while i < n:
        c = t[i]
        if c == "/" and i + 1 < n and t[i + 1] == "/":
            j = t.find("\n", i)
            j = n if j < 0 else j
            blank(i, j)
            i = j
            continue
        if c == "/" and i + 1 < n and t[i + 1] == "*":
            depth = 0
            j = i
            while j < n:
                if t.startswith("/*", j):
                    depth += 1
                    j += 2
                    continue
                if t.startswith("*/", j):
                    depth -= 1
                    j += 2
                    if depth == 0:
                        break
                    continue
                j += 1
            blank(i, j)
            i = j
            continue
        # raw strings r"..", r#".."#, br#".."#
        m = re.match(r'b?r(#*)"', t[i:i + 40]) if c in "rb" and (i == 0 or not (t[i - 1].isalnum() or t[i - 1] == "_")) else None
        if m:
            hashes = m.group(1)
            start = i + m.end()
            end = t.find('"' + hashes, start)
            end = n if end < 0 else end
            blank(start, end)
            i = end + 1 + len(hashes)
            continue
        if c == '"':
            j = i + 1
            while j < n and t[j] != '"':
                j += 2 if t[j] == "\\" else 1
            blank(i + 1, min(j, n))
            i = j + 1
            continue
        if c == "'":
            # char literal vs lifetime
            if i + 1 < n and t[i + 1] == "\\":
                j = t.find("'", i + 2)
                if t[i + 2:i + 3] == "'":
                    j = i + 3  # '\''
                j = n if j < 0 else j
                blank(i + 1, j)
                i = j + 1
                continue
            if i + 2 < n and t[i + 2] == "'":
                blank(i + 1, i + 2)
                i += 3
                continue
        i += 1
    return "".join(out)


ATTR_RE = re.compile(r"\s*#!?\[")
VIS_RE = re.compile(r"^(pub(\s*\(\s*(crate|super|self|in\s+[^)]*)\s*\))?\s+)?")


def take_attrs(s, raw, a, b):
    """Return (attrs list of raw text, index after attrs)."""
    attrs = []
    i = a
    while True:
        m = ATTR_RE.match(s, i, b)
        if not m:
            break
        j = s.index("[", m.start())
        k = match_brace(s, j, "[", "]")
        attrs.append(re.sub(r"\s+", " ", raw[m.start():k + 1].strip()))
        i = k + 1
    return attrs, i


def find_boundary(s, i, end):
    """Next item boundary at nesting depth 0: returns (index, char) with char in '{;'. Handles use-trees and
    const/static initialisers whose braces belong to the item."""
    pd = 0
    start = i
    while i < end:
        c = s[i]
        if c in "([":
            pd += 1
        elif c in ")]":
            pd -= 1
        elif c == "{":
            head = s[start:i]
            if pd > 0:
                i = match_brace(s, i)
            elif re.search(r"(^|\s|\])(pub(\([^)]*\))?\s+)?use\s", " " + head) or \
                    re.search(r"(^|\s|\])(pub(\([^)]*\))?\s+)?(const|static)\s+(?!fn\b)(mut\s+)?\w+\s*:", " " + head) and "=" in head or \
                    re.search(r"(^|\s|\])(pub(\([^)]*\))?\s+)?type\s+\w+.*=", " " + head):
                i = match_brace(s, i)
            else:
                return i, "{"
        elif c == ";" and pd == 0:
            return i, ";"
        elif c == "}" and pd == 0:
            return i, "}"
        i += 1
    return end, ""


def split_top(s, sep=","):
    parts, depth, cur = [], 0, []
    i = 0
    while i < len(s):
        c = s[i]
        if c == "-" and s[i + 1:i + 2] == ">":
            cur.append("->")
            i += 2
            continue
        if c in "([{<":
            depth += 1
        elif c in ")]}>":
            depth -= 1
        if c == sep and depth == 0:
            parts.append("".join(cur))
            cur = []
        else:
            cur.append(c)
        i += 1
    parts.append("".join(cur))
    return parts


def strip_generics(s):
    s = s.strip()
    if s.startswith("<"):
        depth = 0
        for i, c in enumerate(s):
            if c == "-" and s[i + 1:i + 2] == ">":
                continue
            if c == "<":
                depth += 1
            elif c == ">" and (i == 0 or s[i - 1] != "-"):
                depth -= 1
                if depth == 0:
                    return s[i + 1:].strip()
    return s


def base_type(t):
    t = t.strip()
    t = re.sub(r"^(&\s*('\w+\s+)?(mut\s+)?|dyn\s+|\*const\s+|\*mut\s+)", "", t)
    t = t.split("<")[0].strip()
    t = t.split("::")[-1].strip()
    m = re.match(r"[A-Za-z_]\w*", t)
    return m.group(0) if m else ""


def top_level_for(s):
    depth = 0
    i = 0
    while i < len(s):
        c = s[i]
        if c == "-" and s[i + 1:i + 2] == ">":
            i += 2
            continue
        if c in "<([":
            depth += 1
        elif c in ">)]":
            depth -= 1
        elif depth == 0 and s.startswith(" for ", i):
            return i
        i += 1
    return -1


def cfg_of(attrs):
    out = []
    for a in attrs:
        m = re.match(r"#\[cfg\((.*)\)\]$", a)
        if m:
            out.append(re.sub(r"\s+", "", m.group(1)))
    return out


def is_test_only(attrs):
    return any(re.sub(r"\s+", "", a) in ("#[cfg(test)]", "#[test]") for a in attrs)


def is_hidden(attrs):
    return any(re.sub(r"\s+", "", a).startswith("#[doc(hidden)") for a in attrs)

# ----------------------------------------------------------------------------------------------- Rust model

class Module:
    def __init__(self, crate, path, file, parent, decl_pub, cfg):
        self.crate = crate
        self.path = path          # tuple of names below the crate root
        self.file = file
        self.parent = parent
        self.decl_pub = decl_pub
        self.cfg = cfg
        self.children = {}        # name -> Module
        self.uses = []            # (segments tuple, leaf, alias, is_glob)
        self.items = []           # dicts


class RustCrate:
    def __init__(self, ref, crate, root_file):
        self.ref = ref
        self.crate = crate
        self.modules = []
        self.items = []
        self.root = self.load_module(root_file, (), None, True, [], is_root=True)

    def rel(self, f):
        return os.path.relpath(f, self.ref).replace(os.sep, "/")

    def load_module(self, file, path, parent, decl_pub, cfg, is_root=False):
        raw = read(file)
        s = strip_rust(raw)
        mod = Module(self.crate, path, file, parent, decl_pub, cfg)
        self.modules.append(mod)
        if is_root or os.path.basename(file) == "mod.rs":
            child_dir = os.path.dirname(file)
        else:
            child_dir = os.path.splitext(file)[0]
        self.parse_items(s, raw, 0, len(s), mod, ("mod", None), cfg, child_dir)
        return mod

    def line_of(self, raw, idx):
        return raw.count("\n", 0, idx) + 1

    def add(self, mod, raw, idx, kind, owner, name, vis, attrs, cfg, extra=None):
        it = {
            "crate": self.crate, "mod": mod, "file": self.rel(mod.file), "line": self.line_of(raw, idx),
            "kind": kind, "owner": owner or "", "name": name, "vis": vis,
            "cfg": cfg + cfg_of(attrs), "hidden": is_hidden(attrs), "extra": extra or {},
        }
        mod.items.append(it)
        self.items.append(it)
        return it

    def parse_items(self, s, raw, a, b, mod, ctx, cfg, child_dir):
        i = a
        while i < b:
            attrs, hstart = take_attrs(s, raw, i, b)
            j, ch = find_boundary(s, hstart, b)
            if j >= b or ch == "":
                break
            header = re.sub(r"\s+", " ", s[hstart:j]).strip()
            if ch == "}":
                i = j + 1
                continue
            if ch == "{":
                close = match_brace(s, j)
                body = (j + 1, close)
                nxt = close + 1
            else:
                body = None
                nxt = j + 1
            if not is_test_only(attrs):
                self.handle(header, attrs, s, raw, hstart, body, mod, ctx, cfg, child_dir)
            i = nxt

    def handle(self, header, attrs, s, raw, idx, body, mod, ctx, cfg, child_dir):
        kind_ctx, owner = ctx
        vm = VIS_RE.match(header)
        vis = "pub" if vm.group(1) and not vm.group(2) else ("restricted" if vm.group(1) else "")
        rest = header[vm.end():]
        if kind_ctx == "trait":
            vis = "pub"  # trait members share the trait's visibility
        item_cfg = cfg + cfg_of(attrs)

        m = re.match(r"(?:default\s+)?(?:(?:const|async|unsafe|extern\s*(?:\"[^\"]*\")?)\s+)*fn\s+(\w+)", rest)
        if m:
            name = m.group(1)
            if kind_ctx == "mod" and vis == "pub":
                self.add(mod, raw, idx, "fn", "", name, vis, attrs, cfg)
            elif kind_ctx == "impl" and vis == "pub":
                self.add(mod, raw, idx, "method", owner, name, vis, attrs, cfg)
            elif kind_ctx == "trait":
                self.add(mod, raw, idx, "trait_fn", owner, name, vis, attrs, cfg)
            elif kind_ctx == "trait_impl":
                self.add(mod, raw, idx, "trait_impl_fn", owner, name, "pub", attrs, cfg)
            return

        m = re.match(r"(?:unsafe\s+)?impl\b(.*)", rest)
        if m and kind_ctx == "mod":
            h = strip_generics(m.group(1))
            h = re.split(r"\swhere\s", " " + h + " ")[0].strip()
            k = top_level_for(" " + h + " ")
            if body is None:
                return
            if k >= 0:
                hh = " " + h + " "
                trait = base_type(hh[:k].lstrip("!").strip())
                ty = base_type(hh[k + 5:])
                self.add(mod, raw, idx, "impl_trait", ty, trait, "pub", attrs, cfg)
                self.parse_items(s, raw, body[0], body[1], mod, ("trait_impl", ty + ":" + trait), item_cfg, child_dir)
            else:
                ty = base_type(h)
                self.parse_items(s, raw, body[0], body[1], mod, ("impl", ty), item_cfg, child_dir)
            return

        m = re.match(r"(?:unsafe\s+)?(?:auto\s+)?trait\s+(\w+)", rest)
        if m and kind_ctx == "mod":
            name = m.group(1)
            if vis == "pub":
                self.add(mod, raw, idx, "trait", "", name, vis, attrs, cfg)
                if body:
                    self.parse_items(s, raw, body[0], body[1], mod, ("trait", name), item_cfg, child_dir)
            return

        m = re.match(r"(struct|enum|union)\s+(\w+)", rest)
        if m and kind_ctx == "mod":
            kind, name = m.group(1), m.group(2)
            if vis != "pub":
                return
            self.add(mod, raw, idx, kind, "", name, vis, attrs, cfg)
            if body:
                self.parse_fields(s, raw, body, mod, kind, name, item_cfg)
            return

        m = re.match(r"type\s+(\w+)", rest)
        if m:
            if kind_ctx == "mod" and vis == "pub":
                self.add(mod, raw, idx, "type", "", m.group(1), vis, attrs, cfg)
            elif kind_ctx == "trait":
                self.add(mod, raw, idx, "trait_type", owner, m.group(1), vis, attrs, cfg)
            return

        m = re.match(r"(const|static)\s+(?:mut\s+)?(\w+)\s*:", rest)
        if m:
            if kind_ctx == "mod" and vis == "pub":
                self.add(mod, raw, idx, m.group(1), "", m.group(2), vis, attrs, cfg)
            elif kind_ctx == "impl" and vis == "pub":
                self.add(mod, raw, idx, "assoc_const", owner, m.group(2), vis, attrs, cfg)
            elif kind_ctx == "trait":
                self.add(mod, raw, idx, "trait_const", owner, m.group(2), vis, attrs, cfg)
            return

        m = re.match(r"mod\s+(\w+)$", rest)
        if m and kind_ctx == "mod":
            name = m.group(1)
            if name == "tests":
                return
            decl_pub = vis == "pub"
            if body is None:
                pattr = [a for a in attrs if a.startswith("#[path")]
                if pattr:
                    pm = re.search(r'"([^"]+)"', pattr[0])
                    f = os.path.join(child_dir, pm.group(1))
                else:
                    f = os.path.join(child_dir, name + ".rs")
                    if not os.path.exists(f):
                        f = os.path.join(child_dir, name, "mod.rs")
                if not os.path.exists(f):
                    return
                child = self.load_module(f, mod.path + (name,), mod, decl_pub, item_cfg)
            else:
                child = Module(self.crate, mod.path + (name,), mod.file, mod, decl_pub, item_cfg)
                self.modules.append(child)
                self.parse_items(s, raw, body[0], body[1], child, ("mod", None), item_cfg, os.path.join(child_dir, name))
            child.hidden = is_hidden(attrs)
            mod.children[name] = child
            return

        m = re.match(r"use\s+(.*)$", rest)
        if m and kind_ctx == "mod":
            if vis == "pub":
                for segs, leaf, alias, glob in parse_use(m.group(1)):
                    mod.uses.append((segs, leaf, alias, glob, cfg_of(attrs), self.line_of(raw, idx), is_hidden(attrs)))
            return

        m = re.match(r"macro_rules!\s*(\w+)", rest)
        if m:
            if any("macro_export" in a for a in attrs):
                self.add(mod, raw, idx, "macro", "", m.group(1), "pub", attrs, cfg)
            return

        m = re.match(r"((?:\w+::)*)(\w+)!\s*(.*)$", rest)
        if m:
            mac = m.group(2)
            if mac == "actions" and body is None:
                inner = raw[idx:idx + 4000]
                am = re.search(r"actions!\s*\(\s*(\w+)\s*,\s*\[([^\]]*)\]", inner, re.S)
                if am:
                    for nm in re.findall(r"\b([A-Z]\w*)\b", strip_rust(am.group(2))):
                        self.add(mod, raw, idx, "action", am.group(1), nm, "pub", attrs, cfg)
            elif kind_ctx in ("trait", "impl"):
                self.add(mod, raw, idx, "macro_use", owner, mac, "pub", attrs, cfg)
            return

    def parse_fields(self, s, raw, body, mod, kind, owner, cfg):
        a, b = body
        text = s[a:b]
        pos = a
        for part in split_top(text):
            seg_start = pos
            pos += len(part) + 1
            attrs, k = take_attrs(s, raw, seg_start, seg_start + len(part))
            if is_test_only(attrs):
                continue
            p = re.sub(r"\s+", " ", s[k:seg_start + len(part)]).strip()
            if not p:
                continue
            if kind == "enum":
                mm = re.match(r"(\w+)", p)
                if mm:
                    self.add(mod, raw, k, "variant", owner, mm.group(1), "pub", attrs, cfg)
            else:
                mm = re.match(r"pub\s+(\w+)\s*:", p)
                if mm:
                    self.add(mod, raw, k, "field", owner, mm.group(1), "pub", attrs, cfg)


def parse_use(text):
    """Flatten a use tree: returns [(segments tuple, leaf, alias, is_glob)]."""
    text = re.sub(r"\s+", "", text)
    out = []

    def rec(prefix, t):
        if "{" in t and t.endswith("}"):
            k = t.index("{")
            base = [x for x in t[:k].split("::") if x]
            inner = t[k + 1:-1]
            for part in split_top(inner):
                if part:
                    rec(prefix + base, part)
            return
        alias = None
        if "as" in t and re.search(r"[\w*]as\w", t):
            m = re.match(r"(.*?)as(\w+)$", t)
            if m and m.group(1).endswith(tuple("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_")):
                t, alias = m.group(1), m.group(2)
        segs = [x for x in t.split("::") if x]
        if not segs:
            return
        if segs[-1] == "*":
            out.append((tuple(prefix + segs[:-1]), "*", None, True))
        elif segs[-1] == "self":
            out.append((tuple(prefix + segs[:-1][:-1]), (prefix + segs[:-1])[-1], alias, False))
        else:
            out.append((tuple(prefix + segs[:-1]), segs[-1], alias, False))

    rec([], text)
    return out


def resolve_mod(crate, mod, segs):
    cur = mod
    segs = list(segs)
    if segs and segs[0] == "crate":
        cur = crate.root
        segs = segs[1:]
    while segs:
        sname = segs[0]
        if sname == "self":
            pass
        elif sname == "super":
            cur = cur.parent or cur
        elif sname in cur.children:
            cur = cur.children[sname]
        elif cur is mod and sname in crate.root.children and False:
            cur = crate.root.children[sname]
        else:
            return None
        segs = segs[1:]
    return cur


def compute_exports(crate):
    """Mark modules whose pub items are reachable from the crate root, plus named re-exports."""
    exported_mods = set()
    named = []  # (module, name, alias, reexport row)
    external = []
    work = [crate.root]
    exported_mods.add(id(crate.root))
    seen = set()
    while work:
        m = work.pop()
        if id(m) in seen:
            continue
        seen.add(id(m))
        for name in sorted(m.children):
            c = m.children[name]
            if c.decl_pub and not getattr(c, "hidden", False):
                exported_mods.add(id(c))
                work.append(c)
        for segs, leaf, alias, glob, ucfg, line, hidden in m.uses:
            target = resolve_mod(crate, m, segs)
            if glob:
                if target is not None:
                    exported_mods.add(id(target))
                    work.append(target)
                continue
            if target is not None and leaf in target.children:
                exported_mods.add(id(target.children[leaf]))
                work.append(target.children[leaf])
                continue
            if target is not None:
                named.append((target, leaf, alias))
            else:
                external.append((m, segs, leaf, alias, ucfg, line, hidden))
    # explicit names re-exported from non-exported modules
    explicit = {}
    for target, leaf, alias in named:
        explicit.setdefault(id(target), set()).add(leaf)
    return exported_mods, explicit, external


# ----------------------------------------------------------------------------------------------- styles macros

def expand_style_macros(ref):
    """Names generated by gpui_macros/src/styles.rs, keyed by macro name. Returns {macro: [names]}."""
    f = os.path.join(ref, "crates/gpui_macros/src/styles.rs")
    raw = read(f)
    s = strip_rust(raw)
    # list functions: name -> (prefixes/suffixes) from raw text
    lists = {}
    for m in re.finditer(r"fn (\w+_(?:prefixes|suffixes))\(\)\s*->\s*Vec<\w+>\s*\{", s):
        j = s.index("{", m.end() - 1)
        k = match_brace(s, j)
        body = raw[j:k]
        if m.group(1).endswith("prefixes"):
            entries = []
            for pm in re.finditer(r'(?<!\w)prefix:\s*"([^"]*)"(?:,\s*auto_allowed:\s*(true|false))?', body):
                entries.append((pm.group(1), pm.group(2) == "true" if pm.group(2) else None))
            lists[m.group(1)] = entries
        else:
            lists[m.group(1)] = [sm.group(1) for sm in re.finditer(r'(?<!\w)suffix:\s*"([^"]*)"', body)]

    def fn_body(name):
        m = re.search(r"fn " + name + r"\s*\(", s)
        if not m:
            return ""
        j = s.index("{", m.end())
        k = match_brace(s, j)
        return raw[j:k]

    def gen(body):
        names = []
        for gm in re.finditer(r"generate_box_style_methods\(\s*(\w+)\(\),\s*(\w+)\(\)", body):
            for prefix, auto in lists.get(gm.group(1), []):
                names.append(prefix)
                for suf in lists.get(gm.group(2), []):
                    if suf != "auto" or auto:
                        names.append(prefix + ("_" + suf if suf else ""))
                    if suf != "auto":
                        names.append(prefix + "_neg" + ("_" + suf if suf else ""))
        for gm in re.finditer(r"for \w+ in (\w+_prefixes)\(\)\s*\{(.*?)for \w+ in (\w+_suffixes)\(\)", body, re.S):
            for prefix, _ in lists.get(gm.group(1), []):
                names.append(prefix)
                for suf in lists.get(gm.group(3), []):
                    names.append(prefix + ("_" + suf if suf else ""))
        names += re.findall(r"#visibility fn (\w+)", body)
        return names

    out = {}
    for m in re.finditer(r"pub fn (\w+)\(input: TokenStream\)", s):
        body = fn_body(m.group(1))
        names = gen(body)
        if "generate_methods()" in body:
            names += gen(fn_body("generate_methods"))
        out[m.group(1)] = names
    return out


def proc_macros(ref):
    f = os.path.join(ref, "crates/gpui_macros/src/gpui_macros.rs")
    raw = read(f)
    rows = []
    for m in re.finditer(r"#\[proc_macro(_derive|_attribute)?(?:\((\w+)[^)]*\))?\]\s*(?:#\[[^\]]*\]\s*)*pub fn (\w+)", raw):
        kind = {"_derive": "derive", "_attribute": "attr_macro", None: "proc_macro"}[m.group(1)]
        name = m.group(2) if m.group(1) == "_derive" else m.group(3)
        rows.append((kind, name, raw.count("\n", 0, m.start()) + 1))
    return rows

# ----------------------------------------------------------------------------------------------- C# index

def strip_cs(t):
    out = list(t)
    n = len(t)

    def blank(a, b):
        for k in range(a, b):
            if out[k] != "\n":
                out[k] = " "

    def skip_string(i):
        """t[i] starts a string literal (possibly with $/@ prefixes). Returns index after it."""
        j = i
        interp = verbatim = False
        while t[j] in "$@":
            interp |= t[j] == "$"
            verbatim |= t[j] == "@"
            j += 1
        if t.startswith('"""', j):
            q = j
            while q < n and t[q] == '"':
                q += 1
            count = q - j
            end = t.find('"' * count, q)
            end = n if end < 0 else end
            blank(q, end)
            return end + count
        j += 1
        start = j
        while j < n:
            c = t[j]
            if verbatim and c == '"' and t[j + 1:j + 2] == '"':
                j += 2
                continue
            if not verbatim and c == "\\":
                j += 2
                continue
            if c == '"':
                break
            if interp and c == "{":
                if t[j + 1:j + 2] == "{":
                    j += 2
                    continue
                depth = 1
                j += 1
                while j < n and depth:
                    cc = t[j]
                    if cc in '"$@' and (cc == '"' or t[j + 1:j + 2] == '"' or t[j + 1:j + 3] in ('@"', '$"')):
                        j = skip_string(j)
                        continue
                    if cc == "'":
                        j = skip_char(j)
                        continue
                    if cc == "{":
                        depth += 1
                    elif cc == "}":
                        depth -= 1
                    j += 1
                continue
            j += 1
        blank(start, j)
        return j + 1

    def skip_char(i):
        j = i + 1
        if t[j:j + 1] == "\\":
            j += 2
            while j < n and t[j] != "'":
                j += 1
        else:
            j += 1
        if t[j:j + 1] == "'":
            blank(i + 1, j)
            return j + 1
        return i + 1

    i = 0
    while i < n:
        c = t[i]
        if c == "/" and t[i + 1:i + 2] == "/":
            j = t.find("\n", i)
            j = n if j < 0 else j
            blank(i, j)
            i = j
            continue
        if c == "/" and t[i + 1:i + 2] == "*":
            j = t.find("*/", i + 2)
            j = n if j < 0 else j + 2
            blank(i, j)
            i = j
            continue
        if c == '"' or (c in "$@" and re.match(r'[$@]{1,3}"', t[i:i + 4])):
            i = skip_string(i)
            continue
        if c == "'":
            i = skip_char(i)
            continue
        i += 1
    return "".join(out)


CS_TYPE_RE = re.compile(r"\b(class|struct|interface|enum|record(?:\s+struct|\s+class)?)\s+(@?[A-Za-z_]\w*)")
CS_MODS = r"(?:public|internal|protected|private|static|sealed|abstract|partial|readonly|unsafe|new|override|virtual|extern|async|required|ref|file|volatile|const|implicit|explicit|event|fixed)"


class CsIndex:
    def __init__(self, repo):
        self.repo = repo
        self.types = {}     # name -> {"locs": set(), "members": {norm: (name, loc)}, "bases": set(), "public": bool}
        self.members = {}   # norm -> set of (Type.Member, loc)
        self.ext = {}       # target type -> {norm: (name, loc)}
        files = []
        for base in ("src",):
            root = os.path.join(repo, base)
            for dp, dns, fns in os.walk(root):
                dns[:] = sorted(d for d in dns if d not in ("bin", "obj"))
                for fn in sorted(fns):
                    if fn.endswith(".cs"):
                        files.append(os.path.join(dp, fn))
        for f in sorted(files):
            self.parse(f)

    def rel(self, f):
        return os.path.relpath(f, self.repo).replace(os.sep, "/")

    def type_entry(self, name):
        return self.types.setdefault(name, {"locs": set(), "members": {}, "bases": set(), "public": False, "kind": set()})

    def add_member(self, tname, mname, loc, static=False):
        e = self.type_entry(tname)
        k = norm(mname)
        prev = e["members"].get(k)
        if prev is None or loc < prev[1]:
            e["members"][k] = (mname, loc)
        self.members.setdefault(k, set()).add((tname + "." + mname, loc))

    def parse(self, f):
        raw = read(f)
        s = strip_cs(raw)
        rel = self.rel(f)
        self.walk(s, raw, 0, len(s), [], rel, True)

    def line(self, raw, i):
        return raw.count("\n", 0, i) + 1

    def walk(self, s, raw, a, b, stack, rel, outer_public):
        """stack: list of (type name, kind, public)."""
        i = a
        start = a
        pd = 0
        while i < b:
            c = s[i]
            if c in "([":
                pd += 1
            elif c in ")]":
                pd -= 1
            elif c == "{" and pd > 0:
                i = match_brace(s, i)
            elif c == "{":
                head = re.sub(r"\s+", " ", s[start:i]).strip()
                head = re.sub(r"^(\[[^\]]*\]\s*)+", "", head)
                close = match_brace(s, i)
                tm = CS_TYPE_RE.search(head)
                in_type = bool(stack)
                if head.startswith("namespace"):
                    self.walk(s, raw, i + 1, close, stack, rel, outer_public)
                elif tm and "(" not in head[:tm.start()] and "=" not in head[:tm.start()]:
                    name = tm.group(2).lstrip("@")
                    kind = tm.group(1).split()[0]
                    pub = ("public" in head[:tm.start()].split() or (in_type and stack[-1][1] == "interface")) and (not stack or stack[-1][2])
                    if pub:
                        ln0 = self.line(raw, start + (len(s[start:i]) - len(s[start:i].lstrip())))
                        self.record_type(name, kind, head, tm, rel, ln0)
                        pm = re.match(r"\s*(?:<[^(]*?>)?\s*\((.*?)\)", head[tm.end():]) if kind == "record" else None
                        if pm:
                            for p in split_top(pm.group(1)):
                                mm = re.search(r"(\w+)\s*(=.*)?$", p.strip())
                                if mm:
                                    self.add_member(name, mm.group(1), rel + ":" + str(ln0))
                    if kind == "enum":
                        if pub:
                            for part in s[i + 1:close].split(","):
                                mm = re.match(r"\s*(?:\[[^\]]*\]\s*)*(@?[A-Za-z_]\w*)", part)
                                if mm:
                                    self.add_member(name, mm.group(1).lstrip("@"), rel + ":" + str(self.line(raw, i + 1 + s[i + 1:close].find(part))))
                    else:
                        self.walk(s, raw, i + 1, close, stack + [(name, kind, pub)], rel, pub)
                elif in_type:
                    flat = head
                    while re.search(r"\([^()]*\)", flat):
                        flat = re.sub(r"\([^()]*\)", "", flat)
                    if "=" in re.sub(r"=>|==|!=|<=|>=", "", flat) or "=>" in flat:
                        j, _ = self.to_semicolon(s, close + 1, b)
                        self.member(head, stack, rel, self.line(raw, start + (len(s[start:i]) - len(s[start:i].lstrip()))))
                        i = j + 1
                        start = i
                        continue
                    self.member(head, stack, rel, self.line(raw, start + (len(s[start:i]) - len(s[start:i].lstrip()))))
                i = close + 1
                start = i
                continue
            elif c == ";" and pd == 0:
                head = re.sub(r"\s+", " ", s[start:i]).strip()
                head = re.sub(r"^(\[[^\]]*\]\s*)+", "", head)
                ln = self.line(raw, start + (len(s[start:i]) - len(s[start:i].lstrip())))
                rm = re.match(r"(?:" + CS_MODS + r"\s+)*record(?:\s+struct|\s+class)?\s+(\w+)", head)
                dm = re.match(r"(?:" + CS_MODS + r"\s+)*delegate\s+.*?\b(\w+)\s*(?:<[^>]*>)?\s*\(", head)
                if rm and "public" in head.split():
                    self.record_type(rm.group(1), "record", head, None, rel, ln)
                    pm = re.search(r"\((.*)\)", head)
                    if pm:
                        for p in split_top(pm.group(1)):
                            mm = re.search(r"(\w+)\s*(=.*)?$", p.strip())
                            if mm:
                                self.add_member(rm.group(1), mm.group(1), rel + ":" + str(ln))
                elif dm and "public" in head.split():
                    self.record_type(dm.group(1), "delegate", head, None, rel, ln)
                elif stack:
                    self.member(head, stack, rel, ln)
                start = i + 1
            elif c == "}" and pd == 0:
                start = i + 1
            i += 1

    def to_semicolon(self, s, i, b):
        pd = 0
        while i < b:
            c = s[i]
            if c in "([{":
                pd += 1
            elif c in ")]}":
                pd -= 1
            elif c == ";" and pd <= 0:
                return i, ";"
            i += 1
        return b, ""

    def record_type(self, name, kind, head, tm, rel, ln):
        e = self.type_entry(name)
        e["public"] = True
        e["kind"].add(kind)
        e["locs"].add(rel + ":" + str(ln))
        rest = head[tm.end():] if tm else ""
        rest = re.sub(r"^\s*<[^{]*?>", "", rest)
        rest = re.sub(r"^\s*\([^)]*\)", "", rest)
        bm = re.match(r"\s*:\s*(.*?)(\swhere\s|$)", rest)
        if bm:
            for bt in split_top(bm.group(1)):
                bt = bt.strip().split("<")[0].split(".")[-1].strip()
                if bt:
                    e["bases"].add(bt)

    def member(self, head, stack, rel, ln):
        tname, tkind, tpub = stack[-1]
        if not tpub:
            return
        words = head.split()
        if not words:
            return
        if tkind != "interface" and not ("public" in words or "protected" in words):
            return
        if head.startswith(("private ", "internal ")) and "protected" not in words:
            return
        h = head.split("=>")[0] if "=>" in head else head
        if "operator" in words or re.search(r"\bthis\s*\[", h):
            return
        pm = re.search(r"(@?[A-Za-z_]\w*)\s*(<(?:[^()<>]|<(?:[^()<>]|<[^()<>]*>)*>)*>)?\s*\(", h)
        loc = rel + ":" + str(ln)
        if pm and not re.match(r"(?:" + CS_MODS + r"\s+)*event\b", h):
            name = pm.group(1).lstrip("@")
            if name in ("if", "for", "foreach", "while", "switch", "using", "lock", "return", "new", "base", "this", "nameof", "typeof", "default", "sizeof", "when"):
                return
            if name == tname:
                self.add_member(tname, "new", loc)
                return
            self.add_member(tname, name, loc)
            em = re.search(r"\(\s*this\s+(?:ref\s+|in\s+|scoped\s+)?([\w.]+)", h)
            if em and "static" in words:
                target = em.group(1).split(".")[-1]
                gm = re.search(r"\bwhere\s+" + re.escape(target) + r"\s*:\s*([\w.]+)", head)
                if gm:
                    target = gm.group(1).split(".")[-1]
                self.ext.setdefault(target, {})
                k = norm(name)
                prev = self.ext[target].get(k)
                if prev is None or loc < prev[1]:
                    self.ext[target][k] = (tname + "." + name, loc)
            return
        h = re.sub(r"\s*=.*$", "", h)
        mm = re.search(r"(@?[A-Za-z_]\w*)\s*$", h)
        if mm:
            name = mm.group(1).lstrip("@")
            if name in words[:1] and len(words) == 1:
                return
            self.add_member(tname, name, loc)

    def type_members(self, tname, depth=0):
        """members of a type incl. bases (3 levels) and extension methods targeting it."""
        out = {}
        e = self.types.get(tname)
        if e:
            for k, v in e["members"].items():
                out.setdefault(k, (tname + "." + v[0], v[1]))
            if depth < 3:
                for bt in sorted(e["bases"]):
                    for k, v in self.type_members(bt, depth + 1).items():
                        out.setdefault(k, v)
        for k, v in self.ext.get(tname, {}).items():
            out.setdefault(k, v)
        return out

# ----------------------------------------------------------------------------------------------- driver

def file_manifest(ref):
    files = []
    for dp, dns, fns in os.walk(os.path.join(ref)):
        dns[:] = sorted(d for d in dns if d != ".git")
        for fn in sorted(fns):
            files.append(os.path.join(dp, fn))
    out = []
    for f in sorted(files, key=lambda p: os.path.relpath(p, ref).replace(os.sep, "/")):
        rel = os.path.relpath(f, ref).replace(os.sep, "/")
        if os.path.islink(f):
            # symlinks (e.g. LICENSE-APACHE -> ../../LICENSE-APACHE) are hashed by their target text
            out.append((hashlib.sha256(("symlink:" + os.readlink(f)).encode("utf-8")).hexdigest(), rel))
            continue
        with open(f, "rb") as fh:
            out.append((hashlib.sha256(fh.read()).hexdigest(), rel))
    return out


def verify_pin(ref, manifest_path):
    want = {}
    for line in read(manifest_path).split("\n"):
        if line.strip() and not line.startswith("#"):
            h, p = line.split("  ", 1)
            want[p] = h
    have = dict((p, h) for h, p in file_manifest(ref))
    bad = sorted(p for p in want if have.get(p) != want[p])
    extra = sorted(p for p in have if p not in want)
    if bad or extra:
        die("upstream checkout does not match %s: %d changed/missing, %d extra (first: %s)" % (
            manifest_path, len(bad), len(extra), (bad + extra)[0]))


def group_for(rules, crate, file, owner, kind, name):
    for r in rules:
        rk, pat, grp = r[0], r[1], r[2]
        if rk == "owner" and owner and re.fullmatch(pat, owner):
            return grp
        if rk == "path" and file.startswith(pat):
            return grp
    return "other"


def main(argv):
    here = os.path.dirname(os.path.abspath(__file__))
    repo = os.path.abspath(os.path.join(here, "..", ".."))
    ref = None
    out = None
    verify = True
    a = list(argv)
    while a:
        x = a.pop(0)
        if x == "--ref":
            ref = a.pop(0)
        elif x == "--repo":
            repo = os.path.abspath(a.pop(0))
        elif x == "--out":
            out = a.pop(0)
        elif x == "--no-verify-pin":
            verify = False
        elif x == "--write-manifest":
            verify = "write"
        else:
            die("unknown arg " + x)
    if ref is None:
        ref = os.environ.get("GPX_PARITY_REF") or os.path.join(repo, "..", ".reference", "zed-7c643f45")
    ref = os.path.abspath(ref)
    out = os.path.abspath(out or os.path.join(repo, "docs", "parity"))
    os.makedirs(out, exist_ok=True)
    manifest_path = os.path.join(repo, "docs", "parity", "upstream-sha256.txt")
    if verify == "write":
        with open(manifest_path, "w", encoding="utf-8", newline="\n") as f:
            f.write("# sha256  path (relative to the pinned checkout of zed-industries/zed @ %s; .git excluded)\n" % PIN)
            for h, p in file_manifest(ref):
                f.write(h + "  " + p + "\n")
    elif verify:
        verify_pin(ref, manifest_path)

    group_rules = load_tsv(os.path.join(here, "groups.tsv"))
    rows = []

    crates_dir = os.path.join(ref, "crates")
    for crate in sorted(TIERS):
        cdir = os.path.join(crates_dir, crate)
        toml = read(os.path.join(cdir, "Cargo.toml"))
        m = re.search(r"^\[lib\][^\[]*?^path\s*=\s*\"([^\"]+)\"", toml, re.M | re.S)
        root = os.path.join(cdir, m.group(1) if m else "src/lib.rs")
        if crate == "gpui_macros":
            for kind, name, line in proc_macros(ref):
                rows.append(dict(crate=crate, kind=kind, owner="", name=name, file="crates/gpui_macros/src/gpui_macros.rs",
                                 line=line, cfg=[], hidden=False, flags=""))
            continue
        rc = RustCrate(ref, crate, root)
        exported_mods, explicit, external = compute_exports(rc)
        pub_types = {}
        for it in rc.items:
            if it["kind"] in ("struct", "enum", "union", "trait", "type") and it["vis"] == "pub":
                if id(it["mod"]) in exported_mods or it["name"] in explicit.get(id(it["mod"]), ()):
                    pub_types.setdefault(it["name"], it)
        gpui_traits = set()
        for it in rc.items:
            k = it["kind"]
            exp = False
            if k in ("struct", "enum", "union", "trait", "type", "fn", "const", "static", "macro", "action"):
                exp = id(it["mod"]) in exported_mods or it["name"] in explicit.get(id(it["mod"]), ()) or k in ("macro",)
            elif k in ("method", "assoc_const", "field", "variant", "trait_fn", "trait_type", "trait_const", "macro_use"):
                exp = it["owner"] in pub_types
            elif k in ("impl_trait",):
                exp = it["owner"] in pub_types
            elif k == "trait_impl_fn":
                exp = TIERS[crate].startswith(("backend", "renderer")) or crate == "gpui_platform"
            if not exp:
                continue
            flags = []
            if it["hidden"]:
                flags.append("doc-hidden")
            rows.append(dict(crate=crate, kind=k, owner=it["owner"], name=it["name"], file=it["file"], line=it["line"],
                             cfg=it["cfg"], hidden=it["hidden"], flags=",".join(flags)))
        for m_, segs, leaf, alias, ucfg, line, hidden in external:
            if leaf in ("*",):
                continue
            name = alias or leaf
            rows.append(dict(crate=crate, kind="reexport", owner="::".join(segs), name=name,
                             file=rc.rel(m_.file), line=line, cfg=ucfg, hidden=hidden, flags="doc-hidden" if hidden else ""))

    # expand style-helper macro invocations inside traits/impls
    style = expand_style_macros(ref)
    expanded = []
    for r in rows:
        if r["kind"] == "macro_use":
            names = style.get(r["name"])
            if names is None:
                continue
            for nm in names:
                expanded.append(dict(r, kind="trait_fn" if r["crate"] == "gpui" else "method", name=nm, flags="generated:" + r["name"]))
            continue
        expanded.append(r)
    rows = expanded

    # gpui-defined traits only for impl_trait / trait_impl_fn rows
    traits = set(r["name"] for r in rows if r["kind"] == "trait")
    rows = [r for r in rows if not (r["kind"] == "impl_trait" and r["name"] not in traits)]
    rows = [r for r in rows if not (r["kind"] == "trait_impl_fn" and r["owner"].split(":")[-1] not in traits)]
    rows = [r for r in rows if not (r["kind"] == "trait_impl_fn" and r["crate"] == "gpui")]

    # examples
    exdir = os.path.join(ref, "crates", "gpui", "examples")
    for e in sorted(os.listdir(exdir)):
        p = os.path.join(exdir, e)
        if e.endswith(".rs") or (os.path.isdir(p) and e not in ("example_support", "image", "svg")):
            nm = e[:-3] if e.endswith(".rs") else e
            rows.append(dict(crate="gpui", kind="example", owner="", name=nm, file="crates/gpui/examples/" + e, line=1, cfg=[],
                             hidden=False, flags=""))

    # dedupe by (crate, kind, owner, name): keep first location, count definitions
    by = {}
    for r in sorted(rows, key=lambda r: (r["crate"], r["kind"], r["owner"], r["name"], r["file"], r["line"])):
        key = (r["crate"], r["kind"], r["owner"], r["name"])
        if key in by:
            by[key]["defs"] += 1
            for c in r["cfg"]:
                if c not in by[key]["cfg"]:
                    by[key]["cfg"].append(c)
            continue
        r = dict(r)
        r["cfg"] = list(r["cfg"])
        r["defs"] = 1
        by[key] = r
    items = [by[k] for k in sorted(by)]

    inv_rows = []
    for r in items:
        r["group"] = group_for(group_rules, r["crate"], r["file"], r["owner"], r["kind"], r["name"])
        r["id"] = "%s:%s:%s%s" % (r["crate"], r["kind"], (r["owner"] + ".") if r["owner"] else "", r["name"])
        cfg = "&".join(sorted(set(r["cfg"])))
        flags = r["flags"] + ((",defs=%d" % r["defs"]) if r["defs"] > 1 else "")
        inv_rows.append([r["id"], r["crate"], TIERS[r["crate"]], r["group"], r["kind"], r["owner"], r["name"],
                         "%s:%d" % (r["file"], r["line"]), cfg, flags.strip(",")])
    write_tsv(os.path.join(out, "upstream-inventory.tsv"),
              ["id", "crate", "tier", "group", "kind", "owner", "name", "upstream_loc", "cfg", "flags"], inv_rows)

    # ----------------------------------------------------------------------------------- coverage
    cs = CsIndex(repo)
    nmap = {}
    for row in load_tsv(os.path.join(here, "name-map.tsv")):
        if len(row) >= 2:
            nmap[row[0]] = [x.strip() for x in row[1].split(",") if x.strip()]
    rules = []
    for row in load_tsv(os.path.join(here, "rules.tsv")):
        if len(row) >= 3:
            rules.append((re.compile(row[0]), row[1], row[2]))
    examples = {}
    for row in load_tsv(os.path.join(here, "examples-map.tsv")):
        if len(row) >= 2:
            examples[row[0]] = row[1:]

    def type_cands(owner):
        c = nmap.get(owner)
        if c is None:
            c = [owner, "I" + owner, owner + "Extensions"]
        return [x for x in c if x in cs.types or x in cs.ext]

    def alts(name):
        a = [norm(name)]
        if name.endswith("_window") and len(name) > 7:
            a.append(norm(name[:-7]))  # minimize_window -> Minimize
        if name.endswith("_px"):
            a.append(norm(name + "1"))  # Gpx convention: m_px -> MPx1 (src/Gpx/Styling/StyledParity.g.cs header)
        for p in ("set_", "with_", "get_"):
            if name.startswith(p) and len(name) > len(p):
                a.append(norm(name[len(p):]))
        return a

    cov = []
    for r in items:
        rid = r["id"]
        status, sym, loc, note = "missing", "", "", ""
        for rx, st, why in rules:
            if rx.search(rid):
                status, note = st, why
                break
        if status == "missing":
            k = r["kind"]
            own = r["owner"]
            if k == "trait_impl_fn":
                own = own.split(":")[0]
            if k == "example":
                ex = examples.get(r["name"])
                if ex:
                    tgt = ex[0]
                    paths = [p.strip() for p in tgt.split(",") if p.strip()]
                    present = [p for p in paths if os.path.exists(os.path.join(repo, p))]
                    if present:
                        status, sym, loc = "manual", ",".join(present), present[0]
                    if len(ex) > 1:
                        note = ex[1]
            elif k in ("struct", "enum", "union", "trait", "type", "reexport"):
                manual = nmap.get(r["name"])
                cands = type_cands(r["name"])
                if cands:
                    t = cands[0]
                    status = "manual" if manual else "type"
                    sym = t
                    loc = sorted(cs.types[t]["locs"])[0] if t in cs.types and cs.types[t]["locs"] else ""
            elif k in ("fn", "const", "static", "macro", "proc_macro", "derive", "attr_macro", "action"):
                key = (r["owner"] + "." if r["owner"] and k == "action" else "") + r["name"]
                manual = nmap.get("fn:" + r["name"]) or nmap.get(key)
                if manual:
                    for msym in manual:
                        t, _, mname = msym.rpartition(".")
                        mem = cs.type_members(t).get(norm(mname)) if t else None
                        if mem:
                            status, sym, loc = "manual", mem[0], mem[1]
                            break
                        if not t and msym in cs.types:
                            status, sym, loc = "manual", msym, sorted(cs.types[msym]["locs"])[0]
                            break
                if status == "missing":
                    for a_ in alts(r["name"]):
                        hits = sorted(cs.members.get(a_, ()), key=lambda x: (x[1].rsplit(":", 1)[0], x[0]))
                        if hits:
                            status, sym, loc = "name-only", hits[0][0], hits[0][1]
                            break
                        if k in ("action",) and r["name"] in cs.types:
                            status, sym, loc = "type", r["name"], sorted(cs.types[r["name"]]["locs"])[0]
                            break
            elif k == "impl_trait":
                tc = type_cands(own)
                ic = type_cands(r["name"])
                if tc and ic:
                    bases = set()
                    todo = list(tc)
                    seen = set()
                    while todo:
                        x = todo.pop()
                        if x in seen:
                            continue
                        seen.add(x)
                        bases |= cs.types.get(x, {}).get("bases", set())
                        todo += list(cs.types.get(x, {}).get("bases", set()))
                    if any(i in bases for i in ic):
                        status, sym, loc = "type", tc[0] + ":" + [i for i in ic if i in bases][0], sorted(cs.types[tc[0]]["locs"])[0] if cs.types.get(tc[0], {}).get("locs") else ""
                    else:
                        status, sym, note = "partial", tc[0], "type exists; does not implement " + "/".join(ic)
                elif tc:
                    status, sym, note = "partial", tc[0], "type exists; trait has no Gpx counterpart"
            else:
                manual = nmap.get(own + "." + r["name"])
                if manual:
                    for msym in manual:
                        t, _, mname = msym.rpartition(".")
                        mem = cs.type_members(t).get(norm(mname))
                        if mem:
                            status, sym, loc = "manual", mem[0], mem[1]
                            break
                if status == "missing":
                    for t in type_cands(own):
                        mem = None
                        tm = cs.type_members(t)
                        for a_ in alts(r["name"]):
                            mem = tm.get(a_)
                            if mem:
                                break
                        if mem:
                            status, sym, loc = "member", mem[0], mem[1]
                            break
                if status == "missing":
                    for a_ in alts(r["name"]):
                        hits = sorted(cs.members.get(a_, ()), key=lambda x: (x[1].rsplit(":", 1)[0], x[0]))
                        if hits:
                            status, sym, loc = "name-only", hits[0][0], hits[0][1]
                            break
        # Gpx locations are stored as file paths without line numbers: the Gpx tree is edited by many lanes and a line shift
        # must not make coverage.tsv stale. Upstream locations keep their lines (the upstream checkout is pinned).
        loc = loc.rsplit(":", 1)[0] if loc and re.search(r":\d+$", loc) else loc
        cov.append([rid, r["tier"] if "tier" in r else TIERS[r["crate"]], r["group"], r["kind"], status, sym, loc, note])
    write_tsv(os.path.join(out, "coverage.tsv"), ["id", "tier", "group", "kind", "status", "gpx_symbol", "gpx_loc", "note"], cov)

    # summary: tier x status and group x status (core tier)
    statuses = ["member", "type", "manual", "name-only", "partial", "missing", "by-design", "excluded"]
    def table(keyf, filt):
        agg = {}
        for c in cov:
            if not filt(c):
                continue
            k = keyf(c)
            agg.setdefault(k, {s: 0 for s in statuses})
            agg[k][c[4]] = agg[k].get(c[4], 0) + 1
        res = []
        for k in sorted(agg):
            tot = sum(agg[k].values())
            res.append([k] + [agg[k].get(s, 0) for s in statuses] + [tot])
        return res
    summ = [["by-tier:" + r[0]] + r[1:] for r in table(lambda c: c[1], lambda c: True)]
    summ += [["core-group:" + r[0]] + r[1:] for r in table(lambda c: c[2], lambda c: c[1] in ("core", "macros", "platform-glue", "support"))]
    summ += [["core-kind:" + r[0]] + r[1:] for r in table(lambda c: c[3], lambda c: c[1] in ("core", "macros", "platform-glue", "support"))]
    write_tsv(os.path.join(out, "coverage-summary.tsv"), ["bucket"] + statuses + ["total"], summ)
    sys.stdout.write("inventory: %d upstream items, coverage rows %d -> %s\n" % (len(inv_rows), len(cov), out))


if __name__ == "__main__":
    main(sys.argv[1:])
