#!/usr/bin/env python3
"""Creates QGo UAT accounts with fresh random passwords (ASP.NET Core PasswordHasher V3 format:
PBKDF2-HMAC-SHA512, 100k iterations, 16-byte salt, 32-byte subkey) and prints SQL to stdout.
Plaintext credentials are written only to the file given as argv[2] (chmod 600).
Usage: create_uat_accounts.py <Branch name> <credentials-file>
Idempotent: existing emails are skipped (their passwords are NOT changed)."""
import base64, hashlib, os, secrets, string, struct, sys

def aspnet_hash(pw: str) -> str:
    salt = os.urandom(16)
    sub = hashlib.pbkdf2_hmac("sha512", pw.encode(), salt, 100_000, 32)
    return base64.b64encode(b"\x01" + struct.pack(">III", 2, 100_000, 16) + salt + sub).decode()

def new_password() -> str:
    alnum = string.ascii_letters + string.digits
    return "Qg" + "".join(secrets.choice(alnum) for _ in range(10)) + secrets.choice("!@#%") + secrets.choice(string.digits)

branch_name, out = sys.argv[1].replace("'", "''"), sys.argv[2]
accounts = [("uat.manager@qgo.test", "UAT Manager", "staff", 1),
            ("uat.staff1@qgo.test", "UAT Teller 1", "staff", 0),
            ("uat.staff2@qgo.test", "UAT Teller 2", "staff", 0),
            ("uat.customer@qgo.test", "UAT Customer", "customer", None)]
sql = ["SET NOCOUNT ON;", f"DECLARE @b UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.BRANCHES WHERE [Name] = N'{branch_name}' ORDER BY BranchCode);",
       "IF @b IS NULL THROW 50001, 'UAT branch not found', 1;"]
lines = []
for email, name, kind, role in accounts:
    pw = new_password(); h = aspnet_hash(pw)
    if kind == "staff":
        sql.append(f"IF NOT EXISTS (SELECT 1 FROM dbo.STAFF WHERE Email=N'{email}') "
                   f"INSERT dbo.STAFF (Id, Email, PasswordHash, BranchId, [Name], Role, Status) "
                   f"VALUES (NEWID(), N'{email}', N'{h}', @b, N'{name}', {role}, 0);")
    else:
        sql.append(f"IF NOT EXISTS (SELECT 1 FROM dbo.CUSTOMERS WHERE Email=N'{email}') "
                   f"INSERT dbo.CUSTOMERS (Id, Email, Phone, [Name], PasswordHash, EmailVerified, EmailOtpAttempts, PasswordResetOtpAttempts) "
                   f"VALUES (NEWID(), N'{email}', N'0123456789', N'{name}', N'{h}', 1, 0, 0);")
    lines.append(f"{('Manager' if role == 1 else 'Staff' if kind == 'staff' else 'Customer'):9} {email:24} {pw}")
old = os.umask(0o077)
with open(out, "w") as f:
    f.write("\n".join(lines) + "\n")
os.umask(old); os.chmod(out, 0o600)
print("\n".join(sql))
