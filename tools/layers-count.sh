#!/bin/sh
# Prints the four numbers the layers work is measured by. Run from the repository root.
# See the "Layers" row in docs/design/engine.md.
set -e
lines=$(find examples -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -print0 | xargs -0 cat | wc -l | tr -d ' ')
imports=$(grep -rl --include='*.cs' --exclude-dir=bin --exclude-dir=obj 'using Rendition;' examples | wc -l | tr -d ' ')
# The first "Not yet" item under "Scenes in files" lists what a file can't hold, as code spans and plain words.
gap=$(grep -m1 '^- Components that code makes with a call' docs/ecs.md || true)
if [ -z "$gap" ]; then
    missing=0
else
    missing=$(printf '%s' "${gap#*: }" | sed 's/ and /, /g' | tr ',' '\n' | grep -c '[A-Za-z]')
fi
wiring=$(grep -c '[A-Za-z]' tools/layers-wiring.txt || true)
echo "Lines of C# in examples: $lines"
echo "Example files importing Rendition: $imports"
echo "Components a scene file can't hold: $missing"
echo "Examples whose Update is mostly wiring: $wiring"
