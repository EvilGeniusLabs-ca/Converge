#!/usr/bin/env bash
# Build the Converge User Manual PDF from the chapter markdown.
#
# Requires: pandoc + xelatex, with the LaTeX packages fancyhdr, newunicodechar,
# lastpage, caption and float. Fonts (Lato body + DejaVu Sans fallback) are bundled in
# ./fonts and loaded through OSFONTDIR, so no system font install is needed.
#
# On Windows, run it in WSL (Ubuntu with pandoc and texlive-xetex installed):
#   wsl.exe -d Ubuntu-24.04 -- bash -lc 'cd /mnt/d/<repo>/Documentation/Manual && ./build-pdf.sh'
#
# Run from anywhere: ./build-pdf.sh  -->  writes pdf/Converge-User-Manual.pdf
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR/markdown"   # run pandoc here so assets/... image paths resolve

command -v pandoc  >/dev/null 2>&1 || { echo "ERROR: pandoc not found."; exit 1; }
command -v xelatex >/dev/null 2>&1 || { echo "ERROR: xelatex not found - install texlive-xetex."; exit 1; }

mkdir -p ../pdf

# Load the repo-bundled fonts (no system install). XeTeX also searches OSFONTDIR.
export OSFONTDIR="$SCRIPT_DIR/fonts"
MAINFONT="Lato"

# Chapters in numeric order (00-, 01-, ...).
mapfile -t CHAPTERS < <(ls -1 [0-9][0-9]-*.md | sort)
[ ${#CHAPTERS[@]} -gt 0 ] || { echo "ERROR: no NN-*.md chapter files found."; exit 1; }
echo "Building from: ${CHAPTERS[*]}"

# xelatex runs twice inside pandoc when needed; "Page n of N" needs the second run.
pandoc \
  --from=markdown+lists_without_preceding_blankline \
  --pdf-engine=xelatex \
  --toc --toc-depth=2 \
  --number-sections \
  -V documentclass=report \
  -V papersize=letter \
  -V geometry:"letterpaper, top=2cm, bottom=2cm, left=2.2cm, right=2.2cm, includehead, includefoot, headheight=13mm" \
  -V mainfont="$MAINFONT" \
  -V linkcolor=blue -V urlcolor=blue \
  --include-in-header=../header.tex \
  --include-before-body=../cover.tex \
  "${CHAPTERS[@]}" \
  -o ../pdf/Converge-User-Manual.pdf

echo "Wrote $SCRIPT_DIR/pdf/Converge-User-Manual.pdf"
