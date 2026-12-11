#!/usr/bin/env python3
"""Creates 1 Manager + 2 Staff per branch with unique random passwords (ASP.NET PasswordHasher V3).
Usage: create_uat_accounts_all.py <branches.txt: Id|BranchCode|Name per line> <out.csv> > accounts.sql
Login = email: mgr.<code>@qgo.test, staff1.<code>@qgo.test, staff2.<code>@qgo.test (code = BranchCode).
Idempotent in SQL (existing emails skipped). Branch 'Taman Tun Dr Ismail' skipped (has its own uat.* accounts).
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
    if name.strip().lower() == "taman tun dr ismail": continue
    q = name.replace("'", "''")
    for pre, role, rv, label in (("mgr", "Manager", 1, "Manager"), ("staff1", "Staff", 0, "Teller 1"), ("staff2", "Staff", 0, "Teller 2")):
        email = f"{pre}.{code}@qgo.test"; pw = new_password()
        print(f"IF NOT EXISTS (SELECT 1 FROM dbo.STAFF WHERE Email=N'{email}') INSERT dbo.STAFF (Id,Email,PasswordHash,BranchId,[Name],Role,Status) "
              f"VALUES (NEWID(),N'{email}',N'{aspnet_hash(pw)}','{bid}',N'{q} {label}',{rv},0);")
        w.writerow([bid, name, role, email, pw])
f.close()
