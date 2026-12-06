#!/usr/bin/env python3
"""Generate a JWT signing key and PBKDF2 password hashes for YuiImport."""
import argparse, base64, getpass, secrets, hashlib

def password_hash(password: str) -> str:
    salt = secrets.token_bytes(16)
    digest = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, 210_000, dklen=32)
    return base64.b64encode(salt).decode() + "." + base64.b64encode(digest).decode()

parser = argparse.ArgumentParser()
parser.add_argument("--key-only", action="store_true", help="Print only a random 256-bit JWT signing key")
args = parser.parse_args()
if args.key_only:
    print(secrets.token_urlsafe(48))
else:
    print("JWT_SIGNING_KEY=" + secrets.token_urlsafe(48))
    for role in ("ADMIN", "IMPORTER", "READER"):
        password = getpass.getpass(f"{role} password: ")
        if len(password) < 14:
            raise SystemExit("Use a password with at least 14 characters.")
        print(f"AUTH_{role}_PASSWORD_HASH={password_hash(password)}")
