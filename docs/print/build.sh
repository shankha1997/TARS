#!/usr/bin/env bash
# Renders docs/print/*.html to docs/TARS-BRD.pdf and docs/TARS-PRD.pdf with headless Chrome.
# Usage (Git Bash):  bash docs/print/build.sh
set -euo pipefail
cd "$(dirname "$0")"
CHROME="${CHROME:-/c/Program Files/Google/Chrome/Application/chrome.exe}"
for doc in brd prd; do
  [ -f "$doc.html" ] || continue
  url="file:///$(pwd -W 2>/dev/null || pwd)/$doc.html"
  over=$("$CHROME" --headless=new --disable-gpu --virtual-time-budget=15000 --window-size=1000,1200 --dump-dom "$url" 2>/dev/null | grep -o 'data-overflow="[^"]*"' || true)
  echo "$doc: $over"
  out="$(cd .. && (pwd -W 2>/dev/null || pwd))/TARS-$(echo "$doc" | tr a-z A-Z).pdf"
  "$CHROME" --headless=new --disable-gpu --virtual-time-budget=15000 --no-pdf-header-footer --print-to-pdf="$out" "$url" 2>/dev/null
  echo "  -> docs/$(basename "$out")"
done
