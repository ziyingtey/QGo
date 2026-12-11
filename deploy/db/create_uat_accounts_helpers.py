#!/usr/bin/env python3
"""Helpers from create_uat_accounts: Creates QGo UAT accounts with fresh random passwords (ASP.NET Core PasswordHasher V3 format:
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

