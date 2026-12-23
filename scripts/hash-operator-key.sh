#!/usr/bin/env bash
set -euo pipefail

# Generates a PBKDF2-SHA256 hash compatible with CloudCrate:Auth:OperatorKeyHash.
# The key is read without echo and is never written to disk or printed.
# Usage: ./scripts/hash-operator-key.sh

if ! command -v python3 >/dev/null 2>&1; then
  echo "python3 is required on the host to run this helper." >&2
  exit 1
fi

read -r -s -p "Operator key: " key
echo
read -r -s -p "Confirm key: " confirm
echo

if [[ -z "$key" ]]; then
  echo "Key cannot be empty." >&2
  exit 1
fi

if [[ "$key" != "$confirm" ]]; then
  echo "Keys did not match." >&2
  exit 1
fi

OPERATOR_KEY="$key" python3 - <<'PY'
import base64
import hashlib
import os

iterations = 210_000
key = os.environ["OPERATOR_KEY"].encode("utf-8")
salt = os.urandom(16)
derived = hashlib.pbkdf2_hmac("sha256", key, salt, iterations, 32)
print(f"pbkdf2-sha256${iterations}${base64.b64encode(salt).decode()}${base64.b64encode(derived).decode()}")
PY
