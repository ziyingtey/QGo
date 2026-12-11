#!/usr/bin/env python3
"""Builds the UAT pack for testers from docs/uat/scenarios.py:
  - QGo_UAT_Tester_Guide.pdf   (3-page guide, rendered by headless Chrome)
  - QGo_UAT_Workbook.xlsx      (Scenarios, Issue log, SUS)

Usage: python3 docs/uat/build_uat_pack.py [output-dir]    (default: ~/Downloads/QGo-UAT)
Edit docs/uat/scenarios.py and re-run.
"""
import os
import re
import subprocess
import sys
from pathlib import Path

from openpyxl import Workbook
from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from openpyxl.worksheet.datavalidation import DataValidation

sys.path.insert(0, str(Path(__file__).resolve().parent))
from scenarios import SCENARIOS  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path.home() / "Downloads" / "QGo-UAT"
CHROME = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
URL = "https://qgo.eastasia.cloudapp.azure.com"
APK_URL = os.environ.get("QGO_APK_URL", "https://expo.dev/artifacts/eas/V-7Cyn1VVgBYcfJgy_4bIOVID89l2pygYDEk-BJssFQ.apk")
# Optional: Google Sheet link for testers (env QGO_SHEET_URL). Use a link ending in /copy so each tester gets their own copy.
SHEET_URL = os.environ.get("QGO_SHEET_URL", "").strip()

RESULTS = ["Pass", "Fail", "Blocked", "Missing", "Skipped"]
SEVERITY = ["Blocker", "Major", "Minor"]

SUS = [
    "I think that I would like to use QGo frequently.",
    "I found QGo unnecessarily complex.",
    "I thought QGo was easy to use.",
    "I think that I would need the support of a technical person to be able to use QGo.",
    "I found the various functions in QGo were well integrated.",
    "I thought there was too much inconsistency in QGo.",
    "I would imagine that most people would learn to use QGo very quickly.",
    "I found QGo very cumbersome to use.",
    "I felt very confident using QGo.",
    "I needed to learn a lot of things before I could get going with QGo.",
]


# ---------------------------------------------------------------- workbook
def build_workbook(path):
    thin = Side(style="thin", color="BBBBBB")
    border = Border(left=thin, right=thin, top=thin, bottom=thin)
    head_fill = PatternFill("solid", fgColor="1F3A5F")
    head_font = Font(bold=True, color="FFFFFF")
    wrap = Alignment(wrap_text=True, vertical="top")

    def header(ws, titles, widths):
        ws.append(titles)
        for i, w in enumerate(widths, start=1):
            c = ws.cell(row=ws.max_row, column=i)
            c.fill, c.font, c.border = head_fill, head_font, border
            c.alignment = Alignment(wrap_text=True, vertical="center")
            ws.column_dimensions[c.column_letter].width = w
        ws.freeze_panes = f"A{ws.max_row + 1}"  # a string: creating a cell here would leave a blank row

    wb = Workbook()
    wb.remove(wb.active)

    # Sheet 1: Scenarios
    ws = wb.create_sheet("Scenarios")
    header(ws, ["Area", "ID", "Who", "Covers", "What to do", "What should happen", "Result", "Comment"],
           [26, 7, 20, 14, 56, 56, 12, 40])
    scenarios = SCENARIOS
    for sc in scenarios:
        ws.append([sc["area"], sc["id"], sc["who"], sc["covers"], sc["steps"], sc["expected"], "", ""])
        for c in ws[ws.max_row]:
            c.alignment, c.border = wrap, border
    last = ws.max_row
    dv = DataValidation(type="list", formula1='"' + ",".join(RESULTS) + '"', allow_blank=True)
    dv.add(f"G2:G{last}")
    ws.add_data_validation(dv)
    ws["K1"], ws["L1"] = "Summary", "Count"
    for r, label in enumerate(RESULTS, start=2):
        ws[f"K{r}"] = label
        ws[f"L{r}"] = f'=COUNTIF($G$2:$G${last},K{r})'
    ws[f"K{len(RESULTS) + 2}"] = "Not yet marked"
    ws[f"L{len(RESULTS) + 2}"] = f'=COUNTA($B$2:$B${last})-SUM(L2:L{len(RESULTS) + 1})'
    ws["K1"].font = ws["L1"].font = Font(bold=True)
    ws.column_dimensions["K"].width = 24
    ws.auto_filter.ref = f"A1:H{last}"

    # Sheet 2: Issue log
    il = wb.create_sheet("Issue log")
    header(il, ["#", "Test ID", "Date and time", "Tester", "Account / role", "Branch", "What I was doing",
                "What I expected", "What happened", "Severity", "Screenshot (file name or link)", "Phone / browser"],
           [5, 9, 18, 16, 20, 20, 36, 30, 36, 11, 26, 22])
    for n in range(1, 41):
        il.append([n] + [""] * 11)
        for c in il[il.max_row]:
            c.alignment, c.border = wrap, border
    dv2 = DataValidation(type="list", formula1='"' + ",".join(SEVERITY) + '"', allow_blank=True)
    dv2.add("J2:J41")
    il.add_data_validation(dv2)

    # Sheet 3: SUS
    su = wb.create_sheet("Usability survey (SUS)")
    su["A1"] = "Rate each statement from 1 (strongly disagree) to 5 (strongly agree). Answer from your overall impression."
    su["A1"].font = Font(bold=True)
    su.merge_cells("A1:C1")
    su.append([])
    su.append(["#", "Statement", "Your score (1-5)"])
    for c in su[3]:
        c.fill, c.font, c.border = head_fill, head_font, border
    for i, text in enumerate(SUS, start=1):
        su.append([i, text, ""])
        for c in su[su.max_row]:
            c.alignment, c.border = wrap, border
    dv3 = DataValidation(type="whole", operator="between", formula1="1", formula2="5", allow_blank=True)
    dv3.error, dv3.errorTitle = "Enter a whole number from 1 to 5.", "Score"
    dv3.add("C4:C13")
    su.add_data_validation(dv3)
    odd = "+".join(f"(C{r}-1)" for r in (4, 6, 8, 10, 12))
    even = "+".join(f"(5-C{r})" for r in (5, 7, 9, 11, 13))
    su["B15"], su["C15"] = "SUS score (0 to 100, calculated)", f'=IF(COUNT(C4:C13)=10,({odd}+{even})*2.5,"")'
    su["B15"].font = su["C15"].font = Font(bold=True)
    su.column_dimensions["A"].width = 5
    su.column_dimensions["B"].width = 85
    su.column_dimensions["C"].width = 16
    wb.save(path)
    return len(scenarios)


# ---------------------------------------------------------------- pdf guide
HTML = """<!doctype html><html><head><meta charset="utf-8"><style>
@page { size: A4; margin: 15mm 16mm; }
body { font-family: -apple-system, "Helvetica Neue", Arial, sans-serif; font-size: 10pt; line-height: 1.38; color: #1b1b1b; }
h1 { font-size: 20pt; margin: 0 0 2px; color: #1f3a5f; }
.sub { color: #555; margin-bottom: 8px; }
h2 { font-size: 12.5pt; margin: 13px 0 4px; color: #1f3a5f; border-bottom: 1.5px solid #c9d6e8; padding-bottom: 2px; }
p { margin: 3px 0 5px; } ul, ol { margin: 3px 0 5px 18px; padding: 0; } li { margin: 1.5px 0; }
table { border-collapse: collapse; width: 100%; margin: 5px 0 7px; font-size: 9.5pt; }
th, td { border: 1px solid #bbb; padding: 3.5px 6px; text-align: left; vertical-align: top; }
th { background: #eaf0f8; }
.flow { display: flex; align-items: center; justify-content: space-between; margin: 8px 0 3px; }
.box { border: 1.5px solid #1f3a5f; border-radius: 6px; padding: 5px 7px; text-align: center; background: #f4f8fd; min-width: 72px; }
.box small { display: block; color: #555; font-size: 7.5pt; }
.done { background: #e3f4e6; border-color: #2e7d32; }
.arrow { color: #1f3a5f; font-weight: bold; padding: 0 2px; }
.side { display: flex; gap: 14px; margin: 2px 0 6px; font-size: 9pt; color: #444; }
.note { background: #fff7e0; border-left: 4px solid #e0a800; padding: 5px 8px; margin: 6px 0; }
.pb { page-break-before: always; }
a { color: #1f3a5f; word-break: break-all; }
code { background: #f1f1f1; padding: 0 3px; border-radius: 3px; font-size: 9pt; }
</style></head><body>

<h1>QGo UAT Tester Guide</h1>
<div class="sub">Smart Branch Queue &amp; Customer Flow Management System</div>

<h2>About this test</h2>
<p>QGo helps a bank branch manage queues. <b>Customers</b> use a phone app to find a branch, book a time slot, check in and follow
their place in the queue. <b>Staff</b> use a web page to call the next customer. <b>Branch managers</b> use a web dashboard to watch the
branch and set up counters. QGo also predicts waiting time and recommends the best branch.</p>
<p>This test checks whether QGo does what a branch needs, and whether it is easy to use. <b>Everything runs on a test system with test
data</b>, so you can try anything. It may be reset after the test.</p>

<h2>Before you start</h2>
<ul>
<li><b>Customers (Android phone):</b> install the app from <a href="__APK__">__APK__</a> Keep Location and internet on.</li>
<li><b>Staff and managers (computer):</b> open <a href="__URL__">__URL__</a> in Chrome.</li>
<li><b>An email you can open now.</b> Registering sends a 6-digit code. If nothing arrives in 2 minutes, check spam.</li>
<li>The test server may be slow on the first visit. Wait a moment and refresh.</li>
<li><b>Best with two people:</b> one as customer, one as staff. Several tests need both.</li>
</ul>

<h2>Roles: who tests what</h2>
<table>
<tr><th style="width:18%">Role</th><th>What this person can do</th><th style="width:26%">Scenario groups</th></tr>
<tr><td>Customer</td><td>Find and compare branches, book, cancel, check in, track the queue, get notifications.</td><td>Rows with Customer in the Who column</td></tr>
<tr><td>Staff</td><td>See the waiting list, call next, start and end service, skip a customer, change counter availability.</td><td>Rows with Staff in the Who column</td></tr>
<tr><td>Branch manager</td><td>Branch dashboard and analytics, slot capacity, counters and default counter setup, closures.</td><td>Rows with Manager in the Who column</td></tr>
</table>
<p>A good pair: <b>you as the customer, a friend as the staff.</b> The customer books and checks in, the staff calls the ticket.</p>

<h2>How QGo works</h2>
<p>A ticket moves through these steps. The status on the screen tells you where it is.</p>
<div class="flow">
 <div class="box">Booked<small>slot reserved</small></div><div class="arrow">&rarr;</div>
 <div class="box">Checked in<small>joins the queue</small></div><div class="arrow">&rarr;</div>
 <div class="box">Called<small>staff calls it</small></div><div class="arrow">&rarr;</div>
 <div class="box">Serving<small>at the counter</small></div><div class="arrow">&rarr;</div>
 <div class="box done">Completed<small>done</small></div>
</div>
<div class="side"><span>&bull; <b>Cancelled</b>: the customer cancels a booking.</span>
<span>&bull; <b>Missed</b>: the customer does not come after being called (about 5 minutes).</span>
<span>&bull; <b>Walk-in</b> customers skip "Booked" and join the queue at once.</span></div>
<ul>
<li><b>Booking:</b> customers choose a branch, a service and a time slot. Each slot has a limit, so a full slot cannot be booked.</li>
<li><b>Check in:</b> only on the day of the appointment. A booking joins the queue only after check-in.</li>
<li><b>Waiting time:</b> predicted by an AI model from the queue and branch conditions, and updated as the queue moves.</li>
<li><b>Recommended branch:</b> the home screen suggests the branch with the shortest drive plus wait for the service you pick.</li>
</ul>

<h2 class="pb">Test scenarios</h2>
<p>The scenarios are in the <b>UAT workbook</b> __SHEET__ Use the sheet <b>Scenarios</b>. Each has an ID such as <code>S07</code>. There are 41, in ten areas:
account and profile, branches and recommendation, booking, queue and notifications, staff, mixed situations, manager, AI wait time,
time and status edge cases, and other checks. The <b>Covers</b> column keeps the use case numbers (UC) from the project.</p>
<ul>
<li>The <b>Who</b> column says which role is needed.</li>
<li>This is <b>not a checklist you must finish</b>. Do the scenarios for your role, in any order. If a scenario needs an earlier one
(for example check-in needs a booking), do that first.</li>
<li>If you test something that is not listed, add it as a new row.</li>
<li>For each scenario you try, choose a result in the <b>Result</b> column:</li></ul>
<table>
<tr><th style="width:14%">Result</th><th>Use it when</th></tr>
<tr><td>Pass</td><td>What happened matches "What should happen".</td></tr>
<tr><td>Fail</td><td>The result was different, or it did not work. Describe it in the Issue log.</td></tr>
<tr><td>Missing</td><td>The feature does not seem to exist in the app.</td></tr>
<tr><td>Blocked</td><td>You could not try it (for example, no email code arrived).</td></tr>
<tr><td>Skipped</td><td>You chose not to try it.</td></tr>
</table>

<h2>Reporting problems and feedback</h2>
<p>The workbook has three sheets:</p>
<ol>
<li><b>Scenarios:</b> mark each scenario you tried.</li>
<li><b>Issue log:</b> one row per problem. Write what you were doing, what you expected and what happened. Add the time and a screenshot
if you can. Rate it: <b>Blocker</b> (cannot continue), <b>Major</b> (wrong result or very confusing), <b>Minor</b> (small or cosmetic).</li>
<li><b>Usability survey (SUS):</b> ten statements, scored from 1 (strongly disagree) to 5 (strongly agree). Fill it once at the end,
from your overall impression. Do not think too long about each one.</li>
</ol>

<h2>Known limitations during the test</h2>
<p>These are expected. Please do not log them unless something else also goes wrong.</p>
<ul>
<li><b>Waiting time can look too low</b> (even 0 minutes) when the people ahead have booked online but have not checked in yet.
They are counted after they check in.</li>
<li><b>Check-in distance:</b> the rule that you must be near the branch is switched off for this test, so you can check in from anywhere.
Book a slot <b>later today</b> to try check-in (past slots cannot be booked).</li>
<li><b>Walk-in tickets</b> are limited to 3 per phone in 10 minutes.</li>
<li>Emails and notifications can take a minute and sometimes land in spam.</li>
<li>The server may be slow on the first visit after a quiet period.</li>
</ul>

</body></html>
""".replace("__URL__", URL).replace("__APK__", APK_URL).replace(
    "__SHEET__",
    (f'(Google Sheet): <b>{SHEET_URL}</b><br>Opening this link makes your own copy, so fill in your copy.<br>' if SHEET_URL else "(Excel file)."),
)


def build_pdf(out_dir):
    html_path = out_dir / "QGo_UAT_Tester_Guide.html"
    html_path.write_text(HTML)
    pdf_path = out_dir / "QGo_UAT_Tester_Guide.pdf"
    subprocess.run(
        [CHROME, "--headless=new", "--disable-gpu", "--no-pdf-header-footer",
         f"--print-to-pdf={pdf_path}", html_path.as_uri()],
        check=True, capture_output=True, timeout=120,
    )
    html_path.unlink()
    return pdf_path


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    n = build_workbook(OUT / "QGo_UAT_Workbook.xlsx")
    pdf = build_pdf(OUT)
    print(f"scenarios in workbook: {n}")
    print(f"wrote: {pdf}")
    print(f"wrote: {OUT / 'QGo_UAT_Workbook.xlsx'}")
