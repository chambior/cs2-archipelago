#!/usr/bin/env bash
# Build dist/cs2.apworld: a zip of apworld/cs2 (without bytecode) whose cs2/archipelago.json
# also carries the container fields Archipelago reads in a zipped world ("version": the
# container version of Archipelago 0.6.x, "compatible_version": 5), like its own build tool.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
mkdir -p "$root/dist"
python3 -I - "$root/apworld" "$root/dist/cs2.apworld" <<'PY'
import json, pathlib, sys, zipfile
src, out = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
    for f in sorted((src / "cs2").rglob("*")):
        if f.is_dir() or "__pycache__" in f.parts or f.suffix == ".pyc":
            continue
        arc = f.relative_to(src).as_posix()
        if arc == "cs2/archipelago.json":
            manifest = json.loads(f.read_text())
            manifest.update({"version": 7, "compatible_version": 5})
            zf.writestr(arc, json.dumps(manifest, indent=1))
        else:
            zf.write(f, arc)
PY
echo "$root/dist/cs2.apworld ($(du -h "$root/dist/cs2.apworld" | cut -f1))"
