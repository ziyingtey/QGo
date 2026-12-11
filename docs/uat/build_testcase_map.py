#!/usr/bin/env python3
"""Renders the QGo test-case outline (Markdown bullets) as a coloured PDF, one section per page.

Usage: python3 docs/uat/build_testcase_map.py [input.md] [output.pdf]
Defaults: ~/Downloads/QGo-UAT/QGo_Test_Mindmap.md -> ~/Downloads/QGo-UAT/QGo_Test_Cases_Mindmap.pdf
"""
import html
import subprocess
import sys
from pathlib import Path

CHROME = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
SRC = Path(sys.argv[1]) if len(sys.argv) > 1 else Path.home() / "Downloads" / "QGo-UAT" / "QGo_Test_Mindmap.md"
OUT = Path(sys.argv[2]) if len(sys.argv) > 2 else Path.home() / "Downloads" / "QGo-UAT" / "QGo_Test_Cases_Mindmap.pdf"

LABELS = {"steps": "steps", "expected": "expected", "in scope": "inscope", "out of scope": "outscope",
          "setup": "setup", "customer": "customer", "teller": "teller", "manager": "manager",
          "you say": "say", "rehearse first": "rehearse"}


def parse(lines):
    """Sections (## ) hold groups (### ) hold bullet trees. Returns [(title, [(group, [node])])]."""
    sections, root_stack = [], []
    title = group = None
    for raw in lines:
        if not raw.strip() or raw.startswith("# "):
            continue
        if raw.startswith("## "):
            title = raw[3:].strip()
            sections.append((title, []))
            group, root_stack = None, []
        elif raw.startswith("### "):
            group = (raw[4:].strip(), [])
            sections[-1][1].append(group)
            root_stack = []
        elif raw.lstrip().startswith("- "):
            if group is None:
                group = ("", [])
                sections[-1][1].append(group)
            depth = (len(raw) - len(raw.lstrip())) // 2
            node = {"text": raw.lstrip()[2:].strip(), "kids": []}
            root_stack = root_stack[:depth]
            (root_stack[-1]["kids"] if root_stack else group[1]).append(node)
            root_stack.append(node)
    return sections


def render_children(node):
    if not node["kids"]:
        return ""
    ordered = node["text"].lower() == "steps"
    tag = "ol" if ordered else "ul"
    items = "".join(f"<li>{html.escape(k['text'])}{render_children(k)}</li>" for k in node["kids"])
    return f"<{tag}>{items}</{tag}>"


def render_case(case):
    parts = []
    plain = [k for k in case["kids"] if k["text"].lower() not in LABELS]
    for k in case["kids"]:
        label = LABELS.get(k["text"].lower())
        if label:
            parts.append(f'<div class="blk {label}"><b>{html.escape(k["text"])}</b>{render_children(k)}</div>')
    if plain:
        parts.append(f'<div class="blk plain">{render_children({"text": "", "kids": plain})}</div>')
    return f'<div class="case"><div class="ct">{html.escape(case["text"])}</div>{"".join(parts)}</div>'


def build(sections):
    pages = []
    for i, (title, groups) in enumerate(sections):
        body = []
        for gname, nodes in groups:
            if gname:
                body.append(f'<h2>{html.escape(gname)}</h2>')
            body.append("".join(render_case(n) for n in nodes))
        # One continuous flow of columns: sections follow each other with no forced page break.
        pages.append(f'<h1>{html.escape(title)}</h1><div class="cols">{"".join(body)}</div>')
    css = """
@page { size: A3 landscape; margin: 12mm; }
body { font-family: -apple-system, "Helvetica Neue", Arial, sans-serif; font-size: 10.5pt; color: #1b1b1b; }
h1 { background: #1f3a5f; color: #fff; padding: 6px 16px; border-radius: 8px; font-size: 18pt; margin: 14px 0 8px; break-after: avoid; }
h2 { font-size: 13pt; color: #1f3a5f; border-bottom: 2px solid #c9d6e8; padding-bottom: 2px; margin: 8px 0 6px; break-after: avoid; break-inside: avoid; }
.cols { column-count: 4; column-gap: 12px; }
.case { break-inside: avoid; border: 1px solid #c9d6e8; border-radius: 8px; margin: 0 0 8px; overflow: hidden; background: #fff; }
.ct { background: #eaf0f8; color: #1f3a5f; font-weight: 700; padding: 5px 9px; border-bottom: 1px solid #c9d6e8; }
.blk { padding: 4px 9px 4px 8px; border-left: 4px solid #cbd5e1; margin: 4px 0; }
.blk b { display: block; text-transform: uppercase; font-size: 7.5pt; letter-spacing: .7px; margin-bottom: 1px; color: #64748b; }
/* One colour per meaning: grey = steps, green = expected, role colours for who acts, amber = check first */
.steps, .setup, .plain { border-left-color: #94a3b8; }
.expected, .inscope { border-left-color: #2e7d32; } .expected b, .inscope b { color: #2e7d32; }
.outscope { border-left-color: #b45309; } .outscope b { color: #b45309; }
.customer { border-left-color: #2563eb; } .customer b { color: #2563eb; }
.teller { border-left-color: #ea580c; } .teller b { color: #ea580c; }
.manager { border-left-color: #7c3aed; } .manager b { color: #7c3aed; }
.say { border-left-color: #0f766e; background: #f0fdfa; } .say b { color: #0f766e; }
.rehearse { border-left-color: #d97706; background: #fffbeb; } .rehearse b { color: #d97706; }
ul, ol { margin: 2px 0 2px 16px; padding: 0; } li { margin: 1.5px 0; }
.legend { display: flex; gap: 14px; font-size: 9pt; margin: 4px 0 0; }
.legend span::before { content: ""; display: inline-block; width: 10px; height: 10px; border-radius: 2px; margin-right: 5px; vertical-align: middle; background: var(--c); }
"""
    return f'<!doctype html><html><head><meta charset="utf-8"><style>{css}</style></head><body><div class="legend"><span style="--c:#94a3b8">Steps and setup</span><span style="--c:#2e7d32">Expected</span><span style="--c:#2563eb">Customer</span><span style="--c:#ea580c">Teller</span><span style="--c:#7c3aed">Manager</span><span style="--c:#0f766e">What to say</span><span style="--c:#d97706">Check first</span></div>{"".join(pages)}</body></html>'


if __name__ == "__main__":
    sections = parse(SRC.read_text().splitlines())
    tmp = OUT.with_suffix(".html")
    tmp.write_text(build(sections))
    subprocess.run([CHROME, "--headless=new", "--disable-gpu", "--no-pdf-header-footer",
                    f"--print-to-pdf={OUT}", tmp.as_uri()], check=True, capture_output=True, timeout=120)
    tmp.unlink()
    print(f"sections: {len(sections)}\nwrote: {OUT}")
