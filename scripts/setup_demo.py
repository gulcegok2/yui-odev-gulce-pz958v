#!/usr/bin/env python3
"""Create local YUI Import demo accounts and configure a local .env.

Fresh setup:   python scripts/setup_demo.py
Existing env:  python scripts/setup_demo.py --update-existing
The update mode preserves POSTGRES_PASSWORD and unrelated .env settings.
"""
from __future__ import annotations

import argparse
import base64
import hashlib
import secrets
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ENV_PATH = ROOT / ".env"
ITERATIONS = 210_000
DEMO_USERS = (
    ("ADMIN", "demo-admin", "YuiDemoAdmin-2026!"),
    ("IMPORTER", "demo-importer", "YuiDemoImporter-2026!"),
    ("READER", "demo-reader", "YuiDemoReader-2026!"),
)


def password_hash(password: str) -> str:
    salt = secrets.token_bytes(16)
    digest = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, ITERATIONS, dklen=32)
    return f"{base64.b64encode(salt).decode()}.{base64.b64encode(digest).decode()}"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--update-existing",
        action="store_true",
        help="Update demo auth settings in an existing .env while preserving its database password and other settings.",
    )
    args = parser.parse_args()

    existing = ENV_PATH.exists()
    if existing and not args.update_existing:
        print("ERROR: .env already exists; it was not changed.")
        print("To add/replace demo accounts while preserving the existing PostgreSQL password, run:")
        print("  python scripts/setup_demo.py --update-existing")
        return 1
    if not existing and args.update_existing:
        print("ERROR: --update-existing requires an existing .env file.")
        return 1

    original_lines = ENV_PATH.read_text(encoding="utf-8").splitlines() if existing else []
    updates = {
        "JWT_SIGNING_KEY": secrets.token_urlsafe(48),
    }
    if not any(line.partition("=")[0].strip() == "POSTGRES_PASSWORD" for line in original_lines):
        updates["POSTGRES_PASSWORD"] = secrets.token_urlsafe(24)
    for role, username, password in DEMO_USERS:
        updates[f"AUTH_{role}_USERNAME"] = username
        updates[f"AUTH_{role}_PASSWORD_HASH"] = password_hash(password)

    # Replace existing keys in place, retain unrelated variables/comments, append missing keys.
    output: list[str] = []
    written: set[str] = set()
    for line in original_lines:
        key, separator, _ = line.partition("=")
        normalized = key.strip()
        if separator and normalized in updates:
            if normalized not in written:
                output.append(f"{normalized}={updates[normalized]}")
                written.add(normalized)
            continue
        output.append(line)
    if not existing:
        output = ["# LOCAL DEMO ONLY. Public demo passwords; never use in production."]
    for key, value in updates.items():
        if key not in written:
            output.append(f"{key}={value}")

    ENV_PATH.write_text("\n".join(output).rstrip() + "\n", encoding="utf-8", newline="\n")
    try:
        ENV_PATH.chmod(0o600)
    except OSError:
        pass

    print(f"Updated: {ENV_PATH}" if existing else f"Created: {ENV_PATH}")
    if existing:
        print("Preserved existing POSTGRES_PASSWORD and unrelated .env settings.")
    print("\nLOCAL DEMO LOGIN CREDENTIALS (local development only):")
    for role, username, password in DEMO_USERS:
        print(f"{role.title():8} username: {username}  password: {password}")
    print("\nRestart the stack: docker compose up --build")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
