#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# kiln.content / kiln.gameplay: a workshop's recipe list as the running game's code has it (recipe_list_test.cpp over
# recipe_list.h), on the host.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
: "${KILN_OUT:?set KILN_OUT to the build directory}"
out=$KILN_OUT/content-tests
mkdir -p "$out"
echo "== recipe-list-test (host)"
g++ -std=c++20 -O1 -g -Wall -Wextra -fsanitize=address,undefined -fno-sanitize-recover=undefined \
    -I"$here/../../../core/abi" "$here/recipe_list_test.cpp" -o "$out/recipe-list-test"
"$out/recipe-list-test"
# recipe_list.h's patterns are sigdb's own (hole names aside): a game update that changes one there must change it here
python3 -I - "$here/../../recipe_list.h" "$here/../../../../sigdb/symbols/server.d/content.json" <<'PY'
import re, sys
header, sigdb = (open(p, encoding="utf-8").read() for p in sys.argv[1:])
bare = lambda text: re.sub(r"\{[^}]*:", "{", text)
known = {bare(p) for p in re.findall(r'"pattern":\s*"([^"]+)"', sigdb)}
mine = [bare(p) for p in re.findall(r'parse\("([^"]+)"\)', header)]
missing = [p for p in mine if p not in known]
if len(mine) != 3 or missing:
    sys.exit(f"recipe-list-test: FAILED: patterns of recipe_list.h not in sigdb: {missing or mine}")
print("recipe-list-test: the three patterns are sigdb's")
PY
