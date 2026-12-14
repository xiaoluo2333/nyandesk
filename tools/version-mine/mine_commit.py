#!/usr/bin/env python3
"""Create a commit whose 6-character short hash equals its version suffix.

The repository convention is `{version}-{6-char short hash}`, e.g.
`0.0.1-alpha-badc0d`, so the version can only be written after the hash is
known. This tool picks a random 6-hex target, appends a deterministic
`Version-Nonce` trailer to the message and brute-forces the nonce until the
commit object hashes to that prefix, then writes the object and moves the
branch. It never touches the index or the working tree.

Usage:
    python3 tools/version-mine/mine_commit.py --message-file /tmp/msg.md [--branch main]
    python3 tools/version-mine/mine_commit.py --message-file /tmp/msg.md --check
"""

from __future__ import annotations

import argparse
import hashlib
import os
import secrets
import subprocess
import sys
import time
from pathlib import Path


def git(*args: str, text: bool = True) -> str:
    result = subprocess.run(["git", *args], check=True, capture_output=True)
    return result.stdout.decode().strip() if text else result.stdout


def git_optional(*args: str) -> str:
    result = subprocess.run(["git", *args], capture_output=True)
    return result.stdout.decode().strip() if result.returncode == 0 else ""


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--message-file", required=True)
    parser.add_argument("--branch", default=None)
    parser.add_argument("--target", default=None, help="Fixed 6-hex prefix (debugging only).")
    parser.add_argument("--check", action="store_true", help="Print the plan without writing.")
    args = parser.parse_args()

    root = Path(git("rev-parse", "--show-toplevel"))
    os.chdir(root)

    message = Path(args.message_file).read_text(encoding="utf-8")
    if "{hash}" not in message:
        raise SystemExit("The message must contain the {hash} placeholder.")
    if not message.endswith("\n"):
        message += "\n"

    target = args.target or secrets.token_hex(3)
    version = message.splitlines()[0].replace("{hash}", target)
    body = message.replace("{hash}", target)

    tree = git("write-tree")
    parent = git("rev-parse", "HEAD")
    branch = args.branch or git("rev-parse", "--abbrev-ref", "HEAD")

    # Fall back to the previous commit's identity so machines without a local
    # git config still produce commits attributed to the project owner.
    name = git_optional("config", "user.name")
    email = git_optional("config", "user.email")
    if not name or not email:
        previous = git_optional("log", "-1", "--format=%an%x00%ae")
        previous_name, _, previous_email = previous.partition("\0")
        name = name or previous_name or "NyanDesk"
        email = email or previous_email or "nyandesk@localhost"
    now = time.time()
    offset = time.localtime().tm_gmtoff // 60
    sign = "+" if offset >= 0 else "-"
    tz = f"{sign}{abs(offset) // 60:02d}{abs(offset) % 60:02d}"
    identity = f"{{name}} <{{email}}> {int(now)} {tz}"
    author = identity.format(name=name, email=email)
    committer = identity.format(name=name, email=email)

    header = (
        f"tree {tree}\nparent {parent}\nauthor {author}\ncommitter {committer}\n\n{body}"
    ).encode()

    # Constant-width nonce keeps the object length stable so the "commit <len>\0"
    # preamble can be hashed once.
    digits = 12
    nonce_len = len(f"\nVersion-Nonce: {'0' * digits}\n")
    base = header + b"\nVersion-Nonce: "
    commit_prefix = b"commit %d\0" % (len(header) + nonce_len)

    print(f"version={version} mining 6-hex prefix {target} ...", flush=True)
    started = time.time()
    found = None
    attempt = 0
    while True:
        tail = f"{attempt:0{digits}d}\n".encode()
        payload = base + tail
        digest = hashlib.sha1(commit_prefix + payload).hexdigest()
        if digest.startswith(target):
            found = (digest, payload)
            break
        attempt += 1
        if attempt % 4_000_000 == 0:
            rate = attempt / max(time.time() - started, 1e-9)
            print(f"  {attempt} attempts ({rate:,.0f}/s)", flush=True)

    digest, payload = found
    elapsed = time.time() - started
    print(f"found {digest} after {attempt + 1} attempts in {elapsed:.1f}s", flush=True)

    if args.check:
        return 0

    written = subprocess.run(
        ["git", "hash-object", "-t", "commit", "-w", "--stdin"],
        input=payload,
        check=True,
        capture_output=True,
    ).stdout.decode().strip()
    if written != digest:
        raise SystemExit(f"Object hash mismatch: git={written} mined={digest}")

    subprocess.run(["git", "update-ref", f"refs/heads/{branch}", digest, parent], check=True)
    head = git("rev-parse", "HEAD")
    status = git("status", "--porcelain", "--untracked-files=all")
    print(f"branch={branch} HEAD={head} version={version}")
    if status:
        print("warning: working tree is not clean:\n" + status, file=sys.stderr)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
