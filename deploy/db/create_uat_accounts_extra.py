#!/usr/bin/env python3
"""Adds Staff teller3..teller8 per branch (with the existing 1 Manager + 2 Staff => 1 + 8 = 9 per branch, 1 teller per each of the 8 counters).
Usage: create_uat_accounts_extra.py <branches.txt: Id|BranchCode|Name per line> <out.csv> > extra.sql
Login = staff<N>.<BranchCode>@qgo.test (N = 3..8). Idempotent in SQL (existing emails skipped).
Plaintext goes only to the CSV (chmod 600); stdout is SQL with hashes only."""
import csv, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from create_uat_accounts_helpers import aspnet_hash, new_password
rows = [l.rstrip("\n").split("|", 2) for l in open(sys.argv[1]) if l.count("|") >= 2]
old = os.umask(0o077)
f = open(sys.argv[2], "w", newline=""); os.umask(old); os.chmod(sys.argv[2], 0o600)
w = csv.writer(f); w.writerow(["branch_id", "branch_name", "role", "login/email", "password"])
print("SET NOCOUNT ON;")
for bid, code, name in rows:
    q = name.replace("'", "''")
    for n in range(3, 9):
        email = f"staff{n}.{code}@qgo.test"; pw = new_password()
        print(f"IF NOT EXISTS (SELECT 1 FROM dbo.STAFF WHERE Email=N'{email}') INSERT dbo.STAFF (Id,Email,PasswordHash,BranchId,[Name],Role,Status) "
              f"VALUES (NEWID(),N'{email}',N'{aspnet_hash(pw)}','{bid}',N'{q} Teller {n}',0,0);")
        w.writerow([bid, name, "Staff", email, pw])
f.close()
