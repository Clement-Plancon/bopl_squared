#!/usr/bin/env python3
"""Deterministic ZIP for Thunderstore / r2modman: sorted entries, fixed timestamps, forward slashes."""
import os, sys, zipfile

def main(stage, out):
    entries = []
    for root, _, files in os.walk(stage):
        for f in files:
            full = os.path.join(root, f)
            entries.append((os.path.relpath(full, stage).replace(os.sep, "/"), full))
    entries.sort()
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for arc, full in entries:
            info = zipfile.ZipInfo(arc, date_time=(2026, 12, 19, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            with open(full, "rb") as fh:
                z.writestr(info, fh.read())
    print(f"{out}: {len(entries)} files")

if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
