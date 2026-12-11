#!/usr/bin/env python3
"""QGo UAT scenarios as a plain PDF. Usage: python3 docs/uat/build_scenarios.py [output.pdf]"""
import html
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from scenarios import AREAS, SCENARIOS  # noqa: E402

CHROME = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path.home() / "Downloads" / "QGo-UAT" / "QGo_Scenarios.pdf"

CSS = """
@page { size: A4; margin: 14mm 13mm; }
body { font-family: -apple-system, "Helvetica Neue", Arial, sans-serif; font-size: 9.4pt; line-height: 1.35; color: #1b1b1b; }
h1 { font-size: 19pt; color: #1f3a5f; margin: 0 0 2px; }
.sub { color: #555; margin-bottom: 10px; }
h2 { font-size: 12.5pt; color: #1f3a5f; border-bottom: 1.5px solid #c9d6e8; padding-bottom: 2px; margin: 14px 0 5px; break-after: avoid; }
table { width: 100%; border-collapse: collapse; margin-bottom: 4px; }
th, td { border: 1px solid #c9ccd1; padding: 4px 6px; vertical-align: top; text-align: left; }
th { background: #eef2f7; color: #1f3a5f; font-size: 8.6pt; }
tr { break-inside: avoid; }
td.id { font-weight: 700; white-space: nowrap; width: 38px; }
td.who { width: 84px; color: #444; }
td.covers { color: #777; font-size: 8pt; }
.note { background: #f4f6f9; border-left: 3px solid #1f3a5f; padding: 5px 8px; margin: 6px 0; }
"""


def render():
    out = []
    for area in AREAS:
        rows = [s for s in SCENARIOS if s["area"] == area]
        if not rows:
            continue
        body = "".join(
            f'<tr><td class="id">{s["id"]}{" ★" if s["must"] else ""}</td><td class="who">{html.escape(s["who"])}</td>'
            f'<td>{html.escape(s["steps"])}</td><td>{html.escape(s["expected"])}</td></tr>'
            for s in rows)
        out.append(f'<h2>{html.escape(area)}</h2><table><tr><th>ID</th><th>Who</th><th>What to do</th><th>What should happen</th></tr>{body}</table>')
    intro = ''
    return (f'<!doctype html><html><head><meta charset="utf-8"><style>{CSS}</style></head><body>'
            f'<h1>QGo test scenarios</h1><div class="sub">{len(SCENARIOS)} scenarios, grouped by area</div>{intro}{"".join(out)}</body></html>')


if __name__ == "__main__":
    tmp = OUT.with_suffix(".html")
    tmp.write_text(render())
    subprocess.run([CHROME, "--headless=new", "--disable-gpu", "--no-pdf-header-footer",
                    f"--print-to-pdf={OUT}", tmp.as_uri()], check=True, capture_output=True, timeout=120)
    tmp.unlink()
    print(f"scenarios: {len(SCENARIOS)}\nwrote: {OUT}")
